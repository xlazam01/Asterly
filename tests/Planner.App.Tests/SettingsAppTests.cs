using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

public sealed class SettingsAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _local = Directory.CreateTempSubdirectory("asterly-local-").FullName;

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_local, recursive: true);
    }

    private MainViewModel Create(string? local = "use")
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, localFolder: local == "use" ? _local : local)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
    }

    private static string Save(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }

    // ---- the window ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Without_a_settings_file_both_forecast_sources_are_on()
    {
        var empty = Directory.CreateTempSubdirectory("asterly-empty-").FullName;
        try
        {
            var settings = AppSettings.Load(empty);

            Assert.True(settings.WeatherOnStart);
            Assert.True(settings.SeeingOnStart);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_settings_file_from_before_the_forecast_default_turns_both_sources_on_once()
    {
        var folder = Directory.CreateTempSubdirectory("asterly-old-").FullName;
        try
        {
            var path = Path.Combine(folder, AppSettings.FileName);
            File.WriteAllText(path, """{ "weatherOnStart": false, "seeingOnStart": false, "look": "light" }""");   // the old default, saved
            var migrated = AppSettings.Load(folder);
            Assert.True(migrated.WeatherOnStart);
            Assert.True(migrated.SeeingOnStart);
            Assert.Equal("light", migrated.Look);                                   // everything else is kept

            File.WriteAllText(path, """{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": true }""");   // a choice made since
            var chosen = AppSettings.Load(folder);
            Assert.False(chosen.WeatherOnStart);
            Assert.True(chosen.SeeingOnStart);

            chosen.With(look: "dark");                                              // With saves
            Assert.Contains("\"settingsVersion\": 2", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_forecast_sources_are_switched_in_Settings_not_the_toolbar_and_apply_at_once()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(window.GetVisualDescendants().OfType<CheckBox>(), c => c.Name is "WeatherChoice" or "SeeingChoice");
        model.OpenSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.GetVisualDescendants().OfType<CheckBox>(), c => c.Name == "WeatherOnStartSetting" && c.IsEffectivelyVisible);
        Assert.False(model.UseWeather);                              // the test data folder switches both off

        model.Settings.WeatherOnStart = true;
        Assert.False(model.UseWeather);                              // #129: a change waits for Save
        model.Settings.SaveCommand.Execute(null);

        Assert.True(model.UseWeather);                               // in use once saved, not only at the next start
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task Location_and_rig_sit_under_the_Asterly_label_and_the_gear_sits_beside_the_account()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        var brand = Named<Border>("BrandRow");
        var row = Named<Grid>("SiteRigRow");
        var account = Named<Grid>("AccountRow");
        var site = Named<ComboBox>("SiteChoice");
        var rig = Named<ComboBox>("RigChoice");

        Assert.Contains(site, row.GetVisualDescendants());
        Assert.Contains(rig, row.GetVisualDescendants());
        Assert.True(row.TranslatePoint(default, window)!.Value.Y >= brand.TranslatePoint(new Avalonia.Point(0, brand.Bounds.Height), window)!.Value.Y - 1);   // just below the label
        Assert.True(account.TranslatePoint(default, window)!.Value.Y > row.TranslatePoint(default, window)!.Value.Y);
        Assert.DoesNotContain(account.GetVisualDescendants(), v => v is ComboBox);                                 // no longer beside the account
        var gear = Named<Button>("SettingsButton");
        Assert.Contains(gear, account.GetVisualDescendants());
        Assert.Equal(account.TranslatePoint(default, window)!.Value.Y, gear.TranslatePoint(default, window)!.Value.Y, 15);   // on the same line
        Assert.Equal(model.UserName, account.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == model.UserName).Text);
        // Look is in Settings and, by the owner's wish (2026-10-31), in the top bar beside Night mode; never beside the account.
        Assert.Contains(window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "LookChoice"), Named<Border>("HeaderStrip").GetVisualDescendants());
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_gear_opens_the_Settings_page_in_place_of_the_stage_and_Back_returns_to_it()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        var page = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsPage");
        Assert.False(page.IsEffectivelyVisible);
        Assert.True(model.ShowConditions);

        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SettingsButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(page.IsEffectivelyVisible);
        Assert.False(model.ShowConditions);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Border>(), b => b.Name == "RightPanel" && b.IsEffectivelyVisible);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Settings", texts);
        Assert.Contains("Data folder", texts);
        Save(window, "settings-basic");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-settings-basic"));
        model.IsNightMode = false;

        model.Settings.CloseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(page.IsEffectivelyVisible);
        Assert.True(model.ShowConditions);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task Choosing_any_stage_in_the_rail_leaves_Settings_even_the_stage_that_was_showing()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        var rail = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "StageRail");
        rail.Select("Conditions");                                           // Today
        Dispatcher.UIThread.RunJobs();

        model.OpenSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.IsSettingsOpen);
        Assert.Null(rail.SelectedItem);                                   // nothing is marked as chosen while Settings is open

        rail.Select("Conditions");                                           // click Today again
        Dispatcher.UIThread.RunJobs();
        Assert.False(model.IsSettingsOpen);
        Assert.True(model.ShowConditions);
        Assert.Same(model.Stages[0], rail.SelectedItem);

        model.OpenSettingsCommand.Execute(null);
        model.SelectStageCommand.Execute("6");                            // Ctrl+6, Targets
        Assert.False(model.IsSettingsOpen);
        Assert.True(model.IsPickStage);
    }

    // ---- the Basic settings --------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Every_basic_line_starts_from_its_default_and_names_its_source()
    {
        var settings = Create().Settings;

        Assert.All(settings.Rows, r => Assert.Equal("default", r.Source));
        Assert.Equal(new[] { "userAgent", "pickListLength", "recentLimit", "ninaSkyCacheFolder", "hipsFolder" }, settings.Rows.Select(r => r.Key));
        Assert.Equal("25", settings.Rows[1].Text);
        Assert.Equal("8", settings.Rows[2].Text);

        settings.Rows[1].Text = "40";
        Assert.Equal("manual", settings.Rows[1].Source);
        settings.Rows[1].ResetCommand.Execute(null);
        Assert.Equal("25", settings.Rows[1].Text);
        Assert.Equal("default", settings.Rows[1].Source);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public async Task Saving_applies_the_user_agent_the_pick_list_length_and_the_recent_limit_at_once()
    {
        var model = Create();
        await model.RefreshAsync();
        Assert.Equal(2, model.Picks!.Rows.Count);

        model.Settings.Rows.Single(r => r.Key == "pickListLength").Text = "5";
        model.Settings.Rows.Single(r => r.Key == "recentLimit").Text = "1";
        model.Settings.Rows.Single(r => r.Key == "userAgent").Text = "Asterly/0.1 (+https://example.org/contact)";
        model.Settings.SaveCommand.Execute(null);

        var saved = AppSettings.Load(_data.Folder);
        Assert.Equal(5, saved.PickListLength);
        Assert.Equal(1, saved.RecentLimit);
        Assert.Equal("Asterly/0.1 (+https://example.org/contact)", saved.UserAgent);
        Assert.Equal(SaveOutcome.Saved, model.Settings.SaveResults.Single(r => r.Tab == "Basic").Outcome);
        Assert.All(model.Settings.Rows, r => Assert.Null(r.Error));

        foreach (var id in new[] { "NGC3031", "NGC0224" })               // two favourites, each listed as recent (#82)
        {
            model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == id);
            model.ToggleFavouriteCommand.Execute(null);
            await model.ToggleFavouriteCommand.WaitAsync();
        }

        Assert.Single(model.SidebarItems);                              // only one recent target is kept now
    }

    [Theory]
    [Trait("Requirement", "UI-007")]
    [InlineData("pickListLength", "3", "whole number from 5 to 100")]
    [InlineData("pickListLength", "many", "whole number")]
    [InlineData("recentLimit", "0", "whole number from 1 to 30")]
    [InlineData("userAgent", "  ", "must not be empty")]
    [InlineData("dataFolder", "Z:\\nowhere\\at-all", "does not exist")]
    [InlineData("catalogueFolder", "Z:\\nowhere\\at-all", "does not exist")]
    [InlineData("templatePath", "Z:\\nowhere\\t.json", "does not exist")]
    public void A_wrong_line_is_marked_and_nothing_at_all_is_saved(string key, string text, string expected)
    {
        var model = Create();
        var settings = model.Settings;
        settings.Paths.Concat(settings.Rows).Single(r => r.Key == key).Text = text;
        settings.Rows.Single(r => r.Key == "recentLimit").Text = key == "recentLimit" ? text : "3";   // another line that would be valid

        settings.SaveCommand.Execute(null);

        var basic = settings.SaveResults.Single(r => r.Tab == "Basic");
        Assert.Equal(SaveOutcome.Refused, basic.Outcome);
        Assert.StartsWith("Basic: not saved. ", basic.Text);
        Assert.Contains(expected, basic.Text);                         // the line names the field and says why (#323)
        Assert.Contains(expected, settings.Paths.Concat(settings.Rows).Single(r => r.Key == key).Error);
        Assert.Equal(AppSettings.DefaultRecentLimit, AppSettings.Load(_data.Folder).RecentLimit);   // the valid line was not saved either
        Assert.False(File.Exists(Path.Combine(_local, LocalPaths.FileName)));
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_nina_sky_cache_folder_needs_its_index_and_applies_when_saved()
    {
        var model = Create();
        var folder = Directory.CreateDirectory(Path.Combine(_local, "nina-cache")).FullName;
        var row = model.Settings.Rows.Single(r => r.Key == "ninaSkyCacheFolder");

        row.Text = folder;
        model.Settings.SaveCommand.Execute(null);
        Assert.Contains(NinaSkyCache.IndexFile, row.Error);
        Assert.Null(model.NinaSkyCacheFolder);

        File.WriteAllText(Path.Combine(folder, NinaSkyCache.IndexFile), "<ImageCacheInfo />");
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal(folder, model.NinaSkyCacheFolder);
        Assert.Equal(folder, AppSettings.Load(_data.Folder).NinaSkyCacheFolder);

        // #340: written as skyMapCacheFolder; a file with the older ninaSkyCacheFolder still loads.
        var file = Path.Combine(_data.Folder, AppSettings.FileName);
        Assert.DoesNotContain("ninaSkyCacheFolder", File.ReadAllText(file));
        File.WriteAllText(file, File.ReadAllText(file).Replace("skyMapCacheFolder", "ninaSkyCacheFolder"));
        Assert.Equal(folder, AppSettings.Load(_data.Folder).NinaSkyCacheFolder);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Browse_sets_the_path_like_typing_and_a_cancelled_picker_changes_nothing()
    {
        var model = Create();
        var rows = model.Settings.Paths.Concat(model.Settings.Rows).Where(r => r.CanBrowse).ToList();
        Assert.Equal(new[] { "dataFolder", "catalogueFolder", "templatePath", "ninaSkyCacheFolder", "hipsFolder" }, rows.Select(r => r.Key));
        Assert.Equal(PathKind.File, rows.Single(r => r.Key == "templatePath").PathKind);
        Assert.All(rows.Where(r => r.Key != "templatePath"), r => Assert.Equal(PathKind.Folder, r.PathKind));

        var row = model.Settings.Paths.Single(r => r.Key == "catalogueFolder");
        var asked = new List<(PathKind, string)>();
        string? answer = null;
        model.Settings.PickPath = (kind, start) => { asked.Add((kind, start)); return Task.FromResult(answer); };

        var before = row.Text;
        row.BrowseCommand.Execute(null);
        Assert.Equal(before, row.Text);
        Assert.False(model.Settings.HasChanges);

        answer = Path.Combine(_local, "picked");
        row.BrowseCommand.Execute(null);
        Assert.Equal(answer, row.Text);
        Assert.True(row.IsChanged);
        Assert.True(model.Settings.HasChanges);
        Assert.Equal((PathKind.Folder, before), asked[0]);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Folders_are_saved_to_the_local_settings_file_and_a_start_argument_wins_over_them_over_the_defaults()
    {
        var model = Create();
        var catalogue = Directory.CreateDirectory(Path.Combine(_local, "cat")).FullName;
        model.Settings.Paths.Single(r => r.Key == "catalogueFolder").Text = catalogue;

        model.Settings.SaveCommand.Execute(null);

        Assert.Contains("apply at the next start", model.Settings.Message);
        var saved = LocalPaths.Load(_local);
        Assert.Equal(catalogue, saved.CatalogueFolder);
        Assert.Null(saved.DataFolder);                                  // the data folder is still the default or the argument
        Assert.Equal("manual", model.Settings.Paths.Single(r => r.Key == "catalogueFolder").Source);

        Assert.Equal(catalogue, StartupOptions.Parse(Array.Empty<string>(), saved).CatalogueFolder);
        Assert.Equal("other", StartupOptions.Parse(new[] { "--catalogue", "other" }, saved).CatalogueFolder);
        Assert.Equal(StartupOptions.DefaultDataFolder, StartupOptions.Parse(Array.Empty<string>(), new LocalPaths()).DataFolder);
        Assert.Equal("mine", StartupOptions.Parse(Array.Empty<string>(), new LocalPaths("mine")).DataFolder);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public async Task The_default_site_rig_and_forecast_switches_apply_at_the_next_start()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "second.json"), File.ReadAllText(Path.Combine(_data.Folder, "rigs", "main.json")).Replace("\"main\"", "\"second\""));
        var model = Create();
        Assert.Equal("main", model.SelectedRig);
        Assert.False(model.UseWeather);

        model.Settings.DefaultRig = "second";
        model.Settings.WeatherOnStart = true;
        model.Settings.SeeingOnStart = true;
        Assert.Equal(new[] { "Basic" }, model.Settings.ChangedTabs);       // #129: they wait for the page's Save bar
        model.Settings.SaveCommand.Execute(null);

        var next = Create();
        Assert.Equal("second", next.SelectedRig);
        Assert.True(next.UseWeather);
        Assert.True(next.UseSeeing);

        model.Settings.DefaultRig = SettingsViewModel.NoDefault;
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal("main", Create().SelectedRig);                    // back to the first one found
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task Clicking_the_top_bar_look_opens_it_and_choosing_light_turns_the_window_light()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 900 };
        window.Show();
        await model.RefreshAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var look = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "LookChoice");

        // The top bar moves the window when pressed, but not on a control in it: the press must open the list, not start a drag. On
        // Windows a move drag captures the pointer, so the list never opened (a headless window cannot move, hence the rule is checked).
        var strip = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HeaderStrip");
        var inside = look.GetVisualDescendants().OfType<Visual>().Last();
        Assert.False(Controls.WindowChrome.StartsDrag(inside, strip));
        Assert.False(Controls.WindowChrome.StartsDrag(window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "NightChoice"), strip));
        Assert.True(Controls.WindowChrome.StartsDrag(strip.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == model.HeaderTitle), strip));
        Assert.True(Controls.WindowChrome.StartsDrag(strip, strip));
        var at =look.TranslatePoint(new Avalonia.Point(look.Bounds.Width / 2, look.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, Avalonia.Input.MouseButton.Left);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(look.IsDropDownOpen, "the look list did not open");

        look.SelectedItem = "Light";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, window.ActualThemeVariant);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_top_bar_look_is_dark_by_default_applies_at_once_and_settings_follow_it()
    {
        var model = Create();
        Assert.Equal("Dark", model.Look);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, model.ThemeVariant);

        model.Look = "Light";
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, model.ThemeVariant);
        Assert.Equal("light", AppSettings.Load(_data.Folder).Look);           // remembered at once
        Assert.Equal("Light", model.Settings.Look);                            // the Settings page shows it
        Assert.False(model.Settings.HasChanges);                               // and has nothing to save back

        model.Look = "Dark";
        Assert.Equal("dark", AppSettings.Load(_data.Folder).Look);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void One_save_bar_collects_the_changes_of_every_tab_and_revert_puts_them_back()
    {
        // #129: Basic, Expert and the Rig being edited wait for one Save; Revert drops them all.
        var model = Create();
        var settings = model.Settings;
        Assert.False(settings.HasChanges);

        settings.Look = "Light";
        settings.Groups[0].Rows[0].Text = "1";
        settings.RigEditor.Selected = "main";
        settings.RigEditor.ScopeName = "Another scope";
        Assert.Equal(new[] { "Basic", "Expert", "Rigs" }, settings.ChangedTabs);
        Assert.Equal("Unsaved changes on Basic, Expert, Rigs.", settings.ChangesText);

        settings.RevertCommand.Execute(null);
        Assert.False(settings.HasChanges);
        Assert.Equal("Dark", settings.Look);
        Assert.Equal("dark", AppSettings.Load(_data.Folder).Look);           // nothing was written
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Reset_all_puts_every_default_back_and_saves()
    {
        var model = Create();
        model.Settings.Rows.Single(r => r.Key == "pickListLength").Text = "60";
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal(60, AppSettings.Load(_data.Folder).PickListLength);

        model.Settings.ResetCommand.Execute(null);

        Assert.Equal(25, AppSettings.Load(_data.Folder).PickListLength);
        Assert.All(model.Settings.Rows, r => Assert.Equal("default", r.Source));
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Without_a_local_folder_the_paths_are_not_saved_and_the_message_says_so()
    {
        var model = Create(local: null);

        model.Settings.SaveCommand.Execute(null);

        Assert.Contains("cannot be saved in this session", model.Settings.Message);
        Assert.False(File.Exists(Path.Combine(_local, LocalPaths.FileName)));
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Settings_outside_their_range_in_the_file_are_read_as_the_defaults()
    {
        File.WriteAllText(Path.Combine(_data.Folder, AppSettings.FileName), """{ "pickListLength": 9999, "recentLimit": 0, "userAgent": "" }""");

        var settings = AppSettings.Load(_data.Folder);

        Assert.Equal(25, settings.PickListLength);
        Assert.Equal(8, settings.RecentLimit);
        Assert.Equal(PlanService.DefaultUserAgent, settings.UserAgent);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_interface_size_is_remembered_steps_with_the_zoom_command_and_a_value_off_the_list_is_read_as_100_percent()
    {
        var model = Create();
        Assert.Equal(1.0, model.UiScale);

        model.ZoomCommand.Execute("in");
        model.ZoomCommand.Execute("in");
        Assert.Equal(1.25, model.UiScale);
        Assert.Equal("125 %", model.Settings.Size);
        Assert.Equal(1.25, AppSettings.Load(_data.Folder).UiScale);

        model.Settings.Size = "175 %";
        model.Settings.SaveCommand.Execute(null);                     // #129: the page's Save bar applies it
        Assert.True(model.UiScale == 1.75, model.Settings.Message);
        for (var i = 0; i < 10; i++)
            model.ZoomCommand.Execute("in");
        Assert.Equal(2.0, model.UiScale);                               // the largest size stops there
        model.ZoomCommand.Execute("reset");
        Assert.Equal(1.0, model.UiScale);

        File.WriteAllText(Path.Combine(_data.Folder, AppSettings.FileName), """{ "uiScale": 3.3 }""");
        Assert.Equal(1.0, AppSettings.Load(_data.Folder).UiScale);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_window_scales_its_content_and_the_dropdowns_have_captions()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        var host = window.GetVisualDescendants().OfType<LayoutTransformControl>().Single(c => c.Name == "ScaleHost");
        var before = host.Child!.Bounds.Width;

        model.ZoomCommand.Execute("in");
        model.ZoomCommand.Execute("in");
        model.ZoomCommand.Execute("in");
        Dispatcher.UIThread.RunJobs();

        Assert.True(host.Child!.Bounds.Width < before);                 // 150 %: the same window holds less, drawn larger
        Assert.Equal(1650, model.MinWindowWidth);                       // and it may not be made smaller than the layout needs
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Site", texts);                                // the GLOSSARY word (#132)
        Assert.Contains("Rig", texts);
        Save(window, "zoomed-150");
    }

    // ---- the Rig editor ------------------------------------------------------------------------------------------

    private string RigPath(string name) => Path.Combine(_data.Folder, "rigs", name + ".json");

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_rig_editor_shows_the_file_edits_it_in_place_and_keeps_the_fields_it_does_not_know()
    {
        File.WriteAllText(RigPath("main"), File.ReadAllText(RigPath("main")).Replace("\"name\": \"main\"", "\"name\": \"main\", \"note\": \"mine\""));
        var model = Create();
        var editor = model.Settings.RigEditor;
        Assert.Equal(new[] { "main" }, editor.Names);
        Assert.Equal("main", editor.Selected);
        Assert.Equal("900", editor.FocalLength);
        Assert.Equal("L-Pro", editor.Filters.Single().Name);
        Assert.False(editor.NameIsEditable);

        editor.FocalLength = "720";
        editor.Filters[0].FlatExposure = "1,5";
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved ", editor.Message);
        var text = File.ReadAllText(RigPath("main"));
        Assert.Contains("\"note\": \"mine\"", text);
        Assert.Contains("\"focalLengthMm\": 720", text);
        Assert.Contains("\"flatExposureSec\": 1.5", text);
        Assert.Equal(720, Planner.Data.RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_wrong_value_in_the_rig_editor_is_refused_with_the_field_named_and_the_file_is_untouched()
    {
        var before = File.ReadAllText(RigPath("main"));
        var editor = Create().Settings.RigEditor;

        editor.FocalLength = "0";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Focal length must be from 1 to 20000 mm.", editor.Message);

        editor.FocalLength = "long";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Focal length must be a number.", editor.Message);

        editor.FocalLength = "900";
        editor.RemoveFilterCommand.Execute(editor.Filters[0]);
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: List at least one filter.", editor.Message);

        Assert.Equal(before, File.ReadAllText(RigPath("main")));
        editor.RevertCommand.Execute(null);
        Assert.Equal("L-Pro", editor.Filters.Single().Name);              // Revert shows the file again
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_new_rig_is_created_listed_in_the_choices_and_a_taken_name_is_refused()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;

        editor.NewCommand.Execute(null);
        Assert.True(editor.NameIsEditable);
        editor.Name = "wide";
        editor.ScopeName = "Camera lens";
        editor.FocalLength = "135";
        editor.CameraName = "Poseidon-C";
        editor.SensorWidth = "23.5";
        editor.SensorHeight = "15.7";
        editor.PixelSize = "3.76";
        editor.Filters[0].Name = "L-Pro";
        editor.SaveCommand.Execute(null);

        Assert.True(File.Exists(RigPath("wide")));
        Assert.StartsWith("Saved ", editor.Message);
        Assert.Equal("wide", editor.Selected);
        Assert.False(editor.NameIsEditable);
        Assert.Contains("wide", model.RigChoices);                       // the Rig dropdown lists it without a restart
        Assert.Contains("wide", model.Settings.RigChoices);

        editor.NewCommand.Execute(null);
        editor.Name = "main";
        editor.ScopeName = "x";
        editor.FocalLength = "100";
        editor.CameraName = "c";
        editor.SensorWidth = editor.SensorHeight = editor.PixelSize = "1";
        editor.Filters[0].Name = "L";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: There is already a Rig named main.", editor.Message);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public async Task Saving_the_rig_in_use_plans_again_with_it()
    {
        var model = Create();
        await model.RefreshAsync();
        var before = model.SelectedFrame!.FillPercent;

        model.Settings.RigEditor.FocalLength = "450";                     // half the focal length: twice the field of view
        model.Settings.RigEditor.SaveCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();

        Assert.True(model.SelectedFrame!.FillPercent < before);
    }

    [Fact]
    [Trait("Requirement", "FRAME-001")]
    public void The_rig_editor_says_what_the_numbers_mean_on_the_sky_as_they_are_typed()
    {
        var editor = Create().Settings.RigEditor;                          // main: 900 mm, 23.5 x 15.7 mm, 3.76 um

        Assert.Equal("On the sky: 89.8 x 60.0 arcmin, 0.86″/px, matched to typical seeing of 2″ to 3″ (computed)", editor.SkyText);

        editor.FocalLength = "300";
        Assert.StartsWith("On the sky: 269.2 x 179.9 arcmin, 2.59″/px, undersampled", editor.SkyText);
        editor.Reducer = "x";
        Assert.Null(editor.SkyText);                                       // not a number yet: nothing is guessed
        editor.Reducer = "";
        editor.PixelSize = "";
        Assert.Null(editor.SkyText);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_rigs_tab_shows_the_form_and_draws_only_red_and_black_at_night()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Rigs";
        Dispatcher.UIThread.RunJobs();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Optical train", texts);                          // #322: a Rig picks its parts
        Assert.Contains("Telescope", texts);
        Assert.Contains("Filter set (wheel or drawer)", texts);
        Assert.Contains("Guide camera", texts);
        Assert.DoesNotContain("Focal length (mm)", texts);               // the values live on the Parts tab
        Assert.DoesNotContain("Data folder", texts);
        Save(window, "settings-rigs");

        model.Settings.SelectedTab = "Parts";
        model.Settings.Parts.ChooseKindCommand.Execute("Camera");
        model.Settings.Parts.NewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var partTexts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Pixel size (µm)", partTexts);
        Assert.Contains("Dark-flat threshold (s)", partTexts);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "PartNewButton" && b.IsEffectivelyVisible);
        Save(window, "settings-parts");
        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-settings-parts"));
        model.IsNightMode = false;
        model.Settings.SelectedTab = "Rigs";

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-settings-rigs"));
    }

    // ---- the Expert settings -------------------------------------------------------------------------------------

    private static SettingRow Expert(MainViewModel model, string key) => model.Settings.Groups.SelectMany(g => g.Rows).Single(r => r.Key == key);

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_expert_page_lists_every_threshold_by_group_each_at_its_default_with_its_source()
    {
        var settings = Create().Settings;

        Assert.Equal(new[] { "Weather", "Preflight", "Score", "Planning", "Framing", "Flats", "Backup target" }, settings.Groups.Select(g => g.Name).ToList());
        Assert.Equal(Planner.Engine.ThresholdCatalogue.All.Count, settings.Groups.Sum(g => g.Rows.Count));
        Assert.All(settings.Groups.SelectMany(g => g.Rows), r => Assert.Equal("default", r.Source));
        Assert.Equal("30", settings.Groups[0].Rows.Single(r => r.Key == "clearCloudMaxPercent").Text);
        Assert.Equal("0.7", settings.Groups[2].Rows.Single(r => r.Key == "hoursWeight").Text);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public async Task Saving_an_expert_value_writes_only_that_key_plans_again_with_it_and_Today_says_custom_thresholds_are_in_use()
    {
        var model = Create();
        await model.RefreshAsync();
        Assert.Null(model.CustomThresholdsNote);
        var before = double.Parse(model.Picks!.Rows[0].Score, System.Globalization.CultureInfo.InvariantCulture);

        Expert(model, "baseScale").Text = "60";
        Assert.Equal("manual", Expert(model, "baseScale").Source);
        Expert(model, "windWarningMs").Text = "8,0";                      // a comma is fine, and 8 is the default
        Assert.Equal("default", Expert(model, "windWarningMs").Source);
        model.Settings.SaveCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();

        Assert.Equal(new[] { "Expert: saved." }, model.Settings.SaveResults.Where(r => r.Tab == "Expert").Select(r => r.Text));
        var text = File.ReadAllText(Path.Combine(_data.Folder, "thresholds.json"));
        Assert.Contains("\"baseScale\": 60", text);
        Assert.DoesNotContain("windWarningMs", text);
        Assert.Equal("Custom thresholds in use (Settings, Expert).", model.CustomThresholdsNote);
        Assert.True(double.Parse(model.Picks!.Rows[0].Score, System.Globalization.CultureInfo.InvariantCulture) < before);   // a lower base scale, lower scores

        model.Settings.ResetCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();
        Assert.False(File.Exists(Path.Combine(_data.Folder, "thresholds.json")));
        Assert.Null(model.CustomThresholdsNote);
        Assert.Equal(before, double.Parse(model.Picks!.Rows[0].Score, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [Trait("Requirement", "SET-001")]
    [InlineData("windWarningMs", "0", "Enter a number from 1 to 40")]
    [InlineData("hoursWeight", "2", "Enter a number from 0 to 1")]
    [InlineData("goClearHours", "fast", "Enter a number")]
    public void A_wrong_expert_value_is_marked_and_nothing_is_saved(string key, string text, string expected)
    {
        var model = Create();
        Expert(model, key).Text = text;
        model.Settings.Rows.Single(r => r.Key == "recentLimit").Text = "3";

        model.Settings.SaveCommand.Execute(null);

        Assert.Contains(expected, Expert(model, key).Error);
        Assert.False(File.Exists(Path.Combine(_data.Folder, "thresholds.json")));
        Assert.Equal(8, AppSettings.Load(_data.Folder).RecentLimit);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Values_that_contradict_each_other_are_refused_with_the_reason()
    {
        var model = Create();
        Expert(model, "goClearHours").Text = "1";                        // below Marginal's 2 h

        model.Settings.SaveCommand.Execute(null);

        Assert.Contains(model.Settings.SaveResults, r => r is { Outcome: SaveOutcome.Refused, Text: "Expert: not saved. Clear hours for Go must be more than for Marginal." });
        Assert.False(File.Exists(Path.Combine(_data.Folder, "thresholds.json")));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SET-001")]
    public async Task The_expert_tab_shows_the_groups_and_draws_only_red_and_black_at_night()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Expert";
        Dispatcher.UIThread.RunJobs();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Weather", texts);
        Assert.Contains("Clear sky up to cloud cover", texts);
        Assert.DoesNotContain("Data folder", texts);                     // Basic is hidden on the Expert tab
        Save(window, "settings-expert");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-settings-expert"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SET-002")]
    public void A_refused_save_is_shown_beside_the_save_button_with_the_tab_and_field_and_not_again_on_the_tab()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Rigs";
        model.Settings.RigEditor.NewCommand.Execute(null);
        model.Settings.RigEditor.ScopeName = "Esprit";
        Dispatcher.UIThread.RunJobs();

        model.Settings.SaveCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var result = Assert.Single(model.Settings.SaveResults);
        Assert.Equal(SaveOutcome.Refused, result.Outcome);
        Assert.Equal(Planner.Engine.SignalLevel.Red, result.Level);             // the square mark, not hue alone
        Assert.StartsWith("Rigs: not saved. Name is empty.", result.Text);
        Assert.Contains("Unsaved changes on Rigs", model.Settings.ChangesText);

        var bar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsSaveBar");
        var inBar = bar.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains(result.Text, inBar);
        Assert.Single(bar.GetVisualDescendants().OfType<Controls.SignalMark>(), m => m.IsEffectivelyVisible);
        var onTab = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "RigMessage");
        Assert.False(onTab.IsEffectivelyVisible);                               // no second copy at the foot of the tab
        Save(window, "settings-save-refused");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-settings-save-refused"));
    }

    [Theory]
    [Trait("Requirement", "SET-002")]
    [InlineData(true, "Saved data/rigs/main.json.", SaveOutcome.Saved, "Rigs: saved data/rigs/main.json.")]
    [InlineData(false, "Nothing was saved: Name is empty. Telescope is empty.", SaveOutcome.Refused, "Rigs: not saved. Name is empty. Telescope is empty.")]
    [InlineData(false, "Saved data/sites/home.json; the horizons were not saved: damaged.", SaveOutcome.Warning, "Rigs: saved data/sites/home.json; the horizons were not saved: damaged.")]
    public void An_editor_result_is_a_saved_warning_or_refused_line_that_names_the_tab(bool saved, string message, SaveOutcome outcome, string text)
    {
        var result = SaveResult.FromEditor("Rigs", saved, message);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(text, result.Text);
        Assert.Equal(outcome switch { SaveOutcome.Saved => Planner.Engine.SignalLevel.Green, SaveOutcome.Warning => Planner.Engine.SignalLevel.Yellow, _ => Planner.Engine.SignalLevel.Red }, result.Level);
    }

    [Fact]
    [Trait("Requirement", "SET-002")]
    public void A_save_of_one_editor_reports_only_that_tab_and_revert_clears_the_line()
    {
        var model = Create();
        model.Settings.RigEditor.FocalLength = "720";

        model.Settings.SaveCommand.Execute(null);

        var result = Assert.Single(model.Settings.SaveResults);
        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.StartsWith("Rigs: saved ", result.Text);
        Assert.Null(model.Settings.RigEditor.Message);

        model.Settings.RigEditor.FocalLength = "0";
        model.Settings.RevertCommand.Execute(null);
        Assert.Empty(model.Settings.SaveResults);
    }
}
