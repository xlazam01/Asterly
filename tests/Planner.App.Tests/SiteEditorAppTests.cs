using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;

namespace Planner.App.Tests;

/// <summary>The Sites editor of Settings (#145): the Site files and their dated horizons, edited in place.</summary>
public sealed class SiteEditorAppTests : IDisposable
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

    private string SitePath(string name) => Path.Combine(_data.Folder, "sites", name + ".json");

    private string HorizonPath(string name) => Path.Combine(_data.Folder, "horizons", name + ".json");

    private string WriteHrz(string text = "Azimuth,Altitude\n0,10.4\n90,38.3\n180,25.7\n270,23.8\n")
    {
        var path = Path.Combine(_data.Folder, "skyline.hrz");
        File.WriteAllText(path, text);
        return path;
    }

    // ---- the Site ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void The_site_editor_shows_the_file_edits_it_through_the_one_save_bar_and_keeps_the_fields_it_does_not_know()
    {
        File.WriteAllText(SitePath("home"), File.ReadAllText(SitePath("home")).Replace("\"name\": \"home\"", "\"name\": \"home\", \"note\": \"garden\""));
        var model = Create();
        var editor = model.Settings.SiteEditor;
        Assert.Equal(new[] { "home" }, editor.Names);
        Assert.Equal("home", editor.Selected);
        Assert.Equal(("50.0755", "14.4378", "250", "Europe/Prague"), (editor.Latitude, editor.Longitude, editor.Elevation, editor.TimeZone));
        Assert.Equal(("30", "default"), (editor.MinAltitude, editor.MinAltitudeSource));
        Assert.Equal(("permanent", "default"), (editor.Pier, editor.PierSource));
        Assert.Equal("none", editor.SkyKind);
        Assert.False(editor.NameIsEditable);
        Assert.False(model.Settings.HasChanges);

        editor.Elevation = "310";
        editor.Pier = "portable";
        Assert.Equal("manual", editor.PierSource);
        Assert.Contains("Sites", model.Settings.ChangedTabs);
        model.Settings.SaveCommand.Execute(null);

        Assert.False(model.Settings.HasChanges);
        Assert.StartsWith("Sites: saved ", Assert.Single(model.Settings.SaveResults).Text);   // shown in the Save bar (#323)
        var text = File.ReadAllText(SitePath("home"));
        Assert.Contains("\"note\": \"garden\"", text);
        Assert.DoesNotContain("minAltitude", text);                       // the default is not added
        var site = SiteFile.Load(_data.Folder, "home");
        Assert.Equal((310.0, Planner.Engine.PierType.Portable), (site.ElevationM, site.Pier));
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Wrong_input_is_caught_in_the_editor_and_the_file_is_untouched()
    {
        var before = File.ReadAllText(SitePath("home"));
        var model = Create();
        var editor = model.Settings.SiteEditor;

        editor.Latitude = "north";
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal("Sites: not saved. Latitude must be a number.", Assert.Single(model.Settings.SaveResults).Text);

        editor.Latitude = "95";
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal("Sites: not saved. latitude 95 is outside -90 to 90", Assert.Single(model.Settings.SaveResults).Text);

        editor.Latitude = "50";
        editor.TimeZone = "Mars/Base";
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal("Sites: not saved. timeZone 'Mars/Base' is not a known IANA time zone", Assert.Single(model.Settings.SaveResults).Text);

        editor.TimeZone = "Europe/Prague";
        editor.SkyKind = "manualBortle";
        editor.SkyValue = "";
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal("Sites: not saved. Sky darkness needs a value.", Assert.Single(model.Settings.SaveResults).Text);

        Assert.Equal(before, File.ReadAllText(SitePath("home")));
        Assert.True(model.Settings.HasChanges);
        model.Settings.RevertCommand.Execute(null);
        Assert.Equal(("50.0755", "none"), (editor.Latitude, editor.SkyKind));
        Assert.False(model.Settings.HasChanges);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void The_minimum_altitude_and_the_pier_say_where_they_come_from_and_reset_to_their_defaults()
    {
        var editor = Create().Settings.SiteEditor;

        editor.MinAltitude = "25";
        Assert.Equal("manual", editor.MinAltitudeSource);
        editor.ResetMinAltitudeCommand.Execute(null);
        Assert.Equal(("30", "default"), (editor.MinAltitude, editor.MinAltitudeSource));

        editor.Pier = "portable";
        editor.ResetPierCommand.Execute(null);
        Assert.Equal(("permanent", "default"), (editor.Pier, editor.PierSource));
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_sky_darkness_typed_in_the_editor_is_manual_and_a_filed_one_keeps_its_source_until_it_is_changed()
    {
        File.WriteAllText(SitePath("home"), File.ReadAllText(SitePath("home")).Replace(
            "\"timeZone\": \"Europe/Prague\"", "\"timeZone\": \"Europe/Prague\", \"skyDarkness\": { \"kind\": \"modelledSqm\", \"value\": 20.1, \"source\": \"computed\" }"));
        var model = Create();
        var editor = model.Settings.SiteEditor;
        Assert.Equal(("modelledSqm", "20.1", "computed"), (editor.SkyKind, editor.SkyValue, editor.SkySource));

        editor.Elevation = "260";                                          // another field: the sky darkness keeps its source
        model.Settings.SaveCommand.Execute(null);
        Assert.Contains("\"source\": \"computed\"", File.ReadAllText(SitePath("home")));

        editor.SkyKind = "manualBortle";
        editor.SkyValue = "4";
        Assert.Equal("manual", editor.SkySource);
        model.Settings.SaveCommand.Execute(null);
        Assert.Equal(Planner.Engine.Source.Manual, SiteFile.Load(_data.Folder, "home").SkyDarkness!.Source);

        editor.ClearSkyCommand.Execute(null);
        model.Settings.SaveCommand.Execute(null);
        Assert.Null(SiteFile.Load(_data.Folder, "home").SkyDarkness);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_new_site_is_created_listed_in_the_choices_and_a_taken_name_is_refused()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;

        editor.NewCommand.Execute(null);
        Assert.True(editor.NameIsEditable);
        editor.Name = "dark-site";
        editor.Latitude = "49.5";
        editor.Longitude = "16.1";
        editor.Elevation = "600";
        editor.TimeZone = "Europe/Prague";
        model.Settings.SaveCommand.Execute(null);

        Assert.True(File.Exists(SitePath("dark-site")));
        Assert.Equal("dark-site", editor.Selected);
        Assert.False(editor.NameIsEditable);
        Assert.Contains("dark-site", model.Sites);                        // the sidebar lists it without a restart
        Assert.Contains("dark-site", model.Settings.SiteChoices);

        editor.NewCommand.Execute(null);
        editor.Name = "home";
        editor.Latitude = editor.Longitude = editor.Elevation = "1";
        editor.TimeZone = "Europe/Prague";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: There is already a Site named home.", editor.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public async Task Saving_the_site_in_use_plans_again_with_it()
    {
        var model = Create();
        await model.RefreshAsync();
        Assert.Equal("not set", model.SkyDarknessText);

        model.Settings.SiteEditor.SkyKind = "manualBortle";
        model.Settings.SiteEditor.SkyValue = "3";
        model.Settings.SaveCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();

        Assert.StartsWith("Bortle 3", model.SkyDarknessText);
    }

    // ---- the dated horizons --------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void A_horizon_file_is_imported_as_a_dated_horizon_with_its_source_and_saved_beside_the_site()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        Assert.Empty(editor.Horizons);

        editor.ImportHorizonFrom(WriteHrz());

        var horizon = Assert.Single(editor.Horizons);
        Assert.Same(horizon, editor.SelectedHorizon);
        Assert.Equal(("2026-10-21", "NINA horizon: skyline.hrz"), (horizon.Date, horizon.Source));
        Assert.Equal(4, horizon.Points.Count);
        Assert.Contains("NINA horizon, 4 points as given", editor.Message);
        Assert.Contains("Sites", model.Settings.ChangedTabs);

        model.Settings.SaveCommand.Execute(null);

        var entry = Assert.Single(HorizonFile.Entries(_data.Folder, "home"));
        Assert.Equal("NINA horizon: skyline.hrz", entry.Source);
        Assert.Equal(25.7, SiteFile.Load(_data.Folder, "home").HorizonFor(new DateOnly(2026, 11, 1))!.AltitudeAt(180));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void A_file_that_is_not_a_horizon_is_refused_with_the_reason_and_nothing_is_added()
    {
        var editor = Create().Settings.SiteEditor;

        editor.ImportHorizonFrom(WriteHrz("Azimuth,Altitude\n0,ten\n"));

        Assert.Empty(editor.Horizons);
        Assert.Equal("Nothing was imported: line 2: altitude 'ten' is not a number", editor.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Points_are_added_moved_and_removed_on_the_chart_and_an_edited_horizon_becomes_manual()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        editor.ImportHorizonFrom(WriteHrz());
        var horizon = editor.SelectedHorizon!;

        var added = horizon.AddPointAt(135.04, 31.96);
        Assert.Equal(("135", "32"), (added.Azimuth, added.Altitude));     // a tenth of a degree is the chart's step
        Assert.Equal("manual", horizon.Source);
        Assert.Equal(5, horizon.Points.Count);
        Assert.Equal(new[] { 0.0, 90, 135, 180, 270 }, horizon.Points.Select(p => double.Parse(p.Azimuth, System.Globalization.CultureInfo.InvariantCulture)));

        horizon.MovePoint(added, 400, -5);                                  // dragged off the chart: held at its edges
        Assert.Equal(("360", "0"), (added.Azimuth, added.Altitude));

        horizon.RemovePointCommand.Execute(added);
        Assert.Equal(4, horizon.Points.Count);

        horizon.Points[1].Altitude = "40.5";                               // the az / alt fields
        Assert.Equal(40.5, horizon.ChartPoints[1].AltitudeDeg);
        model.Settings.SaveCommand.Execute(null);
        var entry = Assert.Single(HorizonFile.Entries(_data.Folder, "home"));
        Assert.Equal(("manual", 40.5), (entry.Source, entry.Horizon.Points[1].AltitudeDeg));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Wrong_horizon_input_is_caught_in_the_editor()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        editor.ImportHorizonFrom(WriteHrz());
        var horizon = editor.SelectedHorizon!;

        horizon.Points[1].Altitude = "95";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Horizon from 2026-10-21, point 2: altitude must be from 0 to 90.", editor.Message);

        horizon.Points[1].Altitude = "38";
        horizon.Date = "21.10.2026";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Horizon date '21.10.2026' is not a date; use yyyy-MM-dd.", editor.Message);

        horizon.Date = "2026-10-21";
        editor.AddHorizonCommand.Execute(null);                            // a copy of the chosen one, from the same date
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Two horizons are from 2026-10-21; each date may have one horizon.", editor.Message);

        editor.SelectedHorizon!.Points.ToList().ForEach(p => editor.SelectedHorizon.RemovePointCommand.Execute(p));
        editor.SelectedHorizon.Date = "2027-01-01";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Horizon from 2027-01-01 has no points.", editor.Message);

        Assert.False(File.Exists(HorizonPath("home")));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Removing_a_horizon_writes_the_list_without_it()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        editor.ImportHorizonFrom(WriteHrz());
        model.Settings.SaveCommand.Execute(null);

        editor.RemoveHorizonCommand.Execute(editor.SelectedHorizon);
        Assert.Null(editor.SelectedHorizon);
        model.Settings.SaveCommand.Execute(null);

        Assert.Empty(HorizonFile.Entries(_data.Folder, "home"));
        Assert.Null(SiteFile.Load(_data.Folder, "home").HorizonFor(new DateOnly(2027, 1, 1)));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void The_chart_maps_azimuth_north_to_north_and_altitude_up_and_back()
    {
        var size = new Size(720, 300);

        Assert.Equal(HorizonEditorChart.Left, HorizonEditorChart.ToScreen(0, 0, size).X, 6);
        Assert.Equal(size.Width - HorizonEditorChart.Right, HorizonEditorChart.ToScreen(360, 0, size).X, 6);
        Assert.True(HorizonEditorChart.ToScreen(0, 90, size).Y < HorizonEditorChart.ToScreen(0, 0, size).Y);
        var (az, alt) = HorizonEditorChart.ToSky(HorizonEditorChart.ToScreen(123.4, 56.7, size), size);
        Assert.Equal((123.4, 56.7), (Math.Round(az, 6), Math.Round(alt, 6)));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void The_chart_view_zooms_about_the_pointer_pans_and_stays_inside_the_chart()
    {
        var full = HorizonChartView.Full;
        var zoomed = full.Zoom(180, 0, 0.5);
        Assert.Equal(new HorizonChartView(90, 270, 0, 45), zoomed);           // the pointer's point stays where it was
        Assert.False(zoomed.IsFull);
        Assert.Equal(full, full.Zoom(10, 80, 2));                              // never wider than the whole chart

        var deep = Enumerable.Range(0, 40).Aggregate(full, (v, _) => v.Zoom(100, 5, 0.8));
        Assert.Equal((HorizonChartView.MinAzimuthSpan, HorizonChartView.MinAltitudeSpan), (deep.AzimuthSpan, deep.AltitudeSpan));

        Assert.Equal(new HorizonChartView(0, 180, 0, 45), zoomed.Pan(-200, -10));   // held to north and the ground
        Assert.Equal(new HorizonChartView(180, 360, 45, 90), zoomed.Pan(200, 100));

        var size = new Size(720, 300);
        var (az, alt) = HorizonEditorChart.ToSky(HorizonEditorChart.ToScreen(123.4, 6.7, size, zoomed), size, zoomed);
        Assert.Equal((123.4, 6.7), (Math.Round(az, 6), Math.Round(alt, 6)));
        Assert.Equal(HorizonEditorChart.Left, HorizonEditorChart.ToScreen(90, 0, size, zoomed).X, 6);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_site_shown_in_the_sites_tab_can_be_the_one_asterly_opens_with()
    {
        File.WriteAllText(SitePath("field"), File.ReadAllText(SitePath("home")).Replace("\"name\": \"home\"", "\"name\": \"field\""));
        var model = Create();
        Assert.Equal("field", model.SelectedSite);   // no default: the first one found
        var settings = model.Settings;
        settings.SiteEditor.Selected = "home";
        Assert.False(settings.EditedSiteIsDefault);

        settings.EditedSiteIsDefault = true;
        Assert.Equal("home", settings.DefaultSite);                   // the same choice as Site at start on Basic
        Assert.Contains("Basic", settings.ChangedTabs);              // waiting for the Save bar
        settings.SaveCommand.Execute(null);
        Assert.Equal("home", Create().SelectedSite);

        settings.SiteEditor.Selected = "field";
        Assert.False(settings.EditedSiteIsDefault);
        settings.SiteEditor.Selected = "home";
        settings.EditedSiteIsDefault = false;
        settings.SaveCommand.Execute(null);
        Assert.Equal(SettingsViewModel.NoDefault, settings.DefaultSite);
        Assert.Equal("field", Create().SelectedSite);
    }

    [AvaloniaFact]
    [Trait("Requirement", "DATA-010")]
    public async Task The_chart_draws_the_skyline_of_the_sites_photo()
    {
        // Ground up to 20 degrees and a clear sky above it, 2 pixels to the degree from 45 down to -90.
        var folder = Path.Combine(_data.Folder, "landscapes", "home");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "landscape.ini"), """
            [landscape]
            name = Test photo
            type = spherical
            maptex = pano.png
            maptex_top = 45
            maptex_bottom = -90
            angle_rotatez = -90
            """);
        using (var photo = new SkiaSharp.SKBitmap(720, 270))
        {
            for (var y = 0; y < 270; y++)
                for (var x = 0; x < 720; x++)
                    photo.SetPixel(x, y, y < 50 ? SkiaSharp.SKColors.Transparent : new SkiaSharp.SKColor(20, 200, 40));
            using var file = File.Create(Path.Combine(folder, "pano.png"));
            photo.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
        }

        var editor = Create().Settings.SiteEditor;
        Assert.NotNull(editor.Landscape);
        var chart = new HorizonEditorChart { Landscape = editor.Landscape };
        for (var i = 0; i < 100 && chart.Skyline is null; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.NotNull(chart.Skyline);
        chart.View = chart.View.Zoom(180, 10, 0.5);
        Assert.True(chart.IsZoomed);
        chart.FullViewCommand.Execute(null);
        Assert.False(chart.IsZoomed);
        Assert.All(chart.Skyline!, p => Assert.Equal(20, p.AltitudeDeg, 6));

        editor.NewCommand.Execute(null);
        Assert.Null(editor.Landscape);                                // a new Site has no photo yet
    }

    // ---- the page ------------------------------------------------------------------------------------------------

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_sites_tab_shows_the_form_and_the_horizon_chart_and_draws_only_red_and_black_at_night()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        model.Settings.SiteEditor.ImportHorizonFrom(WriteHrz());
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Sites";
        Dispatcher.UIThread.RunJobs();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Time zone", texts);
        Assert.Contains("Dated horizons", texts);
        Assert.Contains(window.GetVisualDescendants().OfType<HorizonEditorChart>(), c => c.IsEffectivelyVisible);
        Assert.DoesNotContain("Focal length (mm)", texts);
        SettingsShots.Save(window, "settings-sites");
        window.GetVisualDescendants().OfType<HorizonEditorChart>().Single().BringIntoView();
        SettingsShots.Save(window, "settings-sites-horizon");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(SettingsShots.Save(window, "night-settings-sites"));
    }

    // ---- light domes (#215) ----------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Light_domes_are_added_checked_and_saved_with_the_site()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        Assert.Empty(editor.LightDomes);

        editor.AddLightDomeCommand.Execute(null);
        Assert.True(editor.IsDirty);
        var dome = Assert.Single(editor.LightDomes);
        dome.Azimuth = "300";
        editor.SaveCommand.Execute(null);
        Assert.StartsWith("Nothing was saved: Light dome 1 needs a name.", editor.Message);

        dome.Name = "Praha";
        dome.Width = "40";
        editor.SaveCommand.Execute(null);
        Assert.StartsWith("Saved ", editor.Message);
        Assert.Equal(new[] { new Planner.Engine.LightDome("Praha", 300, 40) }, SiteFile.Load(_data.Folder, "home").LightDomes);
        Assert.False(editor.IsDirty);

        editor.RemoveLightDomeCommand.Execute(editor.LightDomes[0]);
        editor.SaveCommand.Execute(null);
        Assert.Null(SiteFile.Load(_data.Folder, "home").LightDomes);
    }

    [AvaloniaFact]
    [Trait("Requirement", "DATA-009")]
    public void Devices_are_named_per_place_saved_as_manual_and_a_half_filled_one_is_refused()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        Assert.Equal(new[] { "Site power", "Site camera", "All-sky camera", "Site light" }, editor.Devices.Select(d => d.Title));
        Assert.All(editor.Devices, d => Assert.Equal("", d.Source));

        var power = editor.Devices[0];
        power.Address = "http://192.0.2.31/";
        Assert.True(editor.IsDirty);
        Assert.Equal("manual", power.Source);
        editor.SaveCommand.Execute(null);
        Assert.StartsWith("Nothing was saved: Site power needs a name, a kind and an address", editor.Message);

        power.Name = "Pier power";
        power.Kind = "Shelly";
        editor.SaveCommand.Execute(null);
        Assert.StartsWith("Saved ", editor.Message);
        var saved = Assert.Single(SiteFile.Load(_data.Folder, "home").Devices!);
        Assert.Equal(new Planner.Engine.SiteDevice(Planner.Engine.SiteDeviceRole.Power, "Pier power", "Shelly", "http://192.0.2.31/", null,
            Planner.Engine.Source.Manual, Planner.Engine.DeviceProtocol.Shelly), saved);
        Assert.False(editor.IsDirty);
        Assert.Equal("Pier power", editor.Devices[0].Name);

        editor.Devices[0].Name = editor.Devices[0].Kind = editor.Devices[0].Address = "";
        editor.SaveCommand.Execute(null);
        Assert.Null(SiteFile.Load(_data.Folder, "home").Devices);
    }

    [AvaloniaFact]
    [Trait("Requirement", "DATA-009")]
    public void The_light_can_be_marked_as_powered_through_the_Site_power_and_the_power_can_be_an_MQTT_switch()
    {
        var editor = Create().Settings.SiteEditor;
        var power = editor.Devices[0];
        var light = editor.Devices[3];
        Assert.False(power.CanBeBehindPower);
        Assert.True(light.CanBeBehindPower);
        Assert.Equal(new[] { "Shelly", "zigbee2mqtt" }, power.Protocols);
        Assert.False(power.HasFeed);

        power.Name = "Pier power";
        power.Kind = "Sonoff plug";
        power.Address = "mqtt://192.0.2.10";
        power.Protocol = "zigbee2mqtt";
        Assert.True(power.HasFeed);                  // the topic
        power.Feed = "zigbee2mqtt/Pier plug";
        light.Name = "Pier LED";
        light.Kind = "IKEA LED";
        light.Address = "mqtt://192.0.2.10";
        light.BehindPower = true;
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved ", editor.Message);
        var devices = SiteFile.Load(_data.Folder, "home").Devices!;
        Assert.Equal(Planner.Engine.DeviceProtocol.Zigbee2Mqtt, devices.Single(d => d.Role == Planner.Engine.SiteDeviceRole.Power).Protocol);
        Assert.Equal("zigbee2mqtt/Pier plug", devices.Single(d => d.Role == Planner.Engine.SiteDeviceRole.Power).Feed);
        Assert.Equal(Planner.Engine.SiteDeviceRole.Power, devices.Single(d => d.Role == Planner.Engine.SiteDeviceRole.Light).PoweredBy);
        Assert.True(editor.Devices[3].BehindPower);
        Assert.False(editor.IsDirty);
    }

    [AvaloniaFact]
    [Trait("Requirement", "DATA-009")]
    public void The_all_sky_cameras_sky_circle_is_auto_while_empty_saved_as_manual_and_a_wrong_one_is_refused()
    {
        var editor = Create().Settings.SiteEditor;
        var allSky = editor.Devices[2];
        Assert.True(allSky.HasSkyCircle);
        Assert.False(editor.Devices[1].HasSkyCircle);
        Assert.Equal("auto", allSky.SkyCircleSource);

        allSky.Name = "All-sky camera";
        allSky.Kind = "indi-allsky";
        allSky.Address = "192.0.2.158";
        allSky.CircleX = "0.48";
        Assert.Equal("manual", allSky.SkyCircleSource);
        editor.SaveCommand.Execute(null);
        Assert.Contains("the sky circle needs", editor.Message);

        allSky.CircleY = "0.5";
        allSky.CircleRadius = "0.45";
        editor.SaveCommand.Execute(null);
        Assert.StartsWith("Saved ", editor.Message);
        Assert.Equal(new Planner.Engine.SkyCircle(0.48, 0.5, 0.45), Assert.Single(SiteFile.Load(_data.Folder, "home").Devices!).SkyCircle);

        editor.Devices[2].AutoSkyCircleCommand.Execute(null);
        Assert.Equal("auto", editor.Devices[2].SkyCircleSource);
        editor.SaveCommand.Execute(null);
        Assert.Null(Assert.Single(SiteFile.Load(_data.Folder, "home").Devices!).SkyCircle);
    }

    private SiteEditorViewModel EditorWith(Planner.Core.ICredentialStore store) => new(_data.Folder, _ => { }, () => TestData.Now, "home", store);

    private static void FillCamera(SiteDeviceRow camera, string user, string pass)
    {
        camera.Name = "Cam";
        camera.Kind = "Reolink";
        camera.Address = "192.0.2.51";
        camera.User = user;
        camera.Password = pass;
    }

    [AvaloniaFact]
    [Trait("Requirement", "CRED-004")]
    public void A_device_password_goes_to_the_store_the_user_to_the_Site_file_and_the_field_never_shows_it_again()
    {
        var store = new Planner.Core.MemoryCredentialStore();
        var key = Planner.Core.DeviceLogin.Key("home", Planner.Engine.SiteDeviceRole.Camera);
        var editor = EditorWith(store);
        Assert.Equal("password", editor.Devices[1].PasswordHint);

        FillCamera(editor.Devices[1], "viewer", "s3cret");
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved ", editor.Message);
        Assert.Equal("s3cret", store.Secrets[key]);
        Assert.Equal("viewer", SiteFile.Load(_data.Folder, "home").Devices!.Single().User);
        Assert.DoesNotContain("s3cret", File.ReadAllText(Path.Combine(_data.Folder, "sites", "home.json")));
        Assert.Equal("", editor.Devices[1].Password);
        Assert.Equal("stored, type to replace", editor.Devices[1].PasswordHint);

        var again = EditorWith(store);                                 // a new form reads the state, never the secret
        Assert.Equal("", again.Devices[1].Password);
        Assert.Equal(Planner.Core.SecretState.Stored, again.Devices[1].PasswordState);
    }

    [AvaloniaFact]
    [Trait("Requirement", "CRED-004")]
    public void An_empty_password_field_keeps_the_stored_one_typing_replaces_it_and_no_user_removes_it()
    {
        var store = new Planner.Core.MemoryCredentialStore();
        var key = Planner.Core.DeviceLogin.Key("home", Planner.Engine.SiteDeviceRole.Camera);
        var editor = EditorWith(store);
        FillCamera(editor.Devices[1], "viewer", "first");
        editor.SaveCommand.Execute(null);

        editor.Devices[1].Address = "192.0.2.52";                   // another field, the password left empty
        editor.SaveCommand.Execute(null);
        Assert.Equal("first", store.Secrets[key]);

        editor.Devices[1].Password = "two";
        editor.SaveCommand.Execute(null);
        Assert.Equal("two", store.Secrets[key]);

        editor.Devices[1].User = "";                                   // no login any more: nothing is kept
        editor.SaveCommand.Execute(null);
        Assert.Empty(store.Secrets);
        Assert.Null(SiteFile.Load(_data.Folder, "home").Devices!.Single().User);
    }

    [AvaloniaFact]
    [Trait("Requirement", "CRED-004")]
    public void A_store_that_cannot_keep_the_password_is_said_and_the_Site_is_still_saved()
    {
        var editor = EditorWith(new Planner.Core.UnavailableCredentialStore("none on this system"));

        FillCamera(editor.Devices[1], "viewer", "s3cret");
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved ", editor.Message);
        Assert.Contains("Site camera: the password was not kept, the credential store (none on this system) is unavailable.", editor.Message);
        Assert.Equal("viewer", SiteFile.Load(_data.Folder, "home").Devices!.Single().User);
        Assert.Equal("credential store unavailable", editor.Devices[1].PasswordHint);
    }
}

internal static class SettingsShots
{
    public static string Save(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }
}
