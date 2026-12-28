using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Export.Nina;
using Planner.Export.Polaris;

namespace Planner.App.Tests;

/// <summary>Export for a chosen station and Send (STN-004, STN-005), against fakes: nothing here reaches a real station.</summary>
public sealed class SendAppTests : IDisposable
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json");
    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
    private readonly TestData _data = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-send-").FullName;

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private const string FullRig = """
        { "schemaVersion": 1, "name": "full",
          "scope": { "name": "Refractor", "focalLengthMm": 550 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
          "filters": [ { "name": "IR Cut", "kind": "broadband", "role": "uvIrCut" }, { "name": "L-Pro", "kind": "broadband", "role": "lightPollution" },
                       { "name": "L-Extreme", "kind": "narrowband", "role": "dualBand" } ],
          "flatsMethod": "panel" }
        """;

    private sealed class FakeSender : IStationSender
    {
        public SendInspection Inspection { get; set; } = new(true, true, "Idle", new[] { "an empty sequence" }, null);
        public SendOutcome Outcome { get; set; } = new(true, new[] { "Target name is empty" }, null);
        public List<(string Call, string Station, string? Password, string? Json)> Calls { get; } = new();
        public TaskCompletionSource? Hold { get; set; }

        public Task<SendInspection> InspectAsync(Station station, string? password, CancellationToken cancellationToken)
        {
            Calls.Add(("inspect", station.Name, password, null));
            return Task.FromResult(Inspection);
        }

        public async Task<SendOutcome> SendAsync(Station station, string? password, string sequenceJson, CancellationToken cancellationToken)
        {
            Calls.Add(("send", station.Name, password, sequenceJson));
            if (Hold is { } hold)
                await hold.Task;
            return Outcome;
        }
    }

    private (MainViewModel Model, StationsViewModel Stations, FakeSender Sender, MemoryCredentialStore Credentials) Create(string? template)
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "full.json"), FullRig);
        _data.WriteCatalogue();
        File.WriteAllText(Path.Combine(_folder, StationsFile.FileName), """{ "stations": [] }""");
        var credentials = new MemoryCredentialStore();
        var stations = new StationsViewModel(_folder, credentials, (_, _, _) => Task.FromResult(StationStatus.Failed("not asked", Now)), () => Now);
        var sender = new FakeSender();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, template, stations: stations, sender: sender)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "full",
        };
        return (model, stations, sender, credentials);
    }

    private static void AddNina(StationsViewModel stations, string name = "AstroPC")
    {
        stations.FormKind = "NINA";
        stations.FormName = name;
        stations.FormHost = "astropc";
        stations.AddCommand.Execute(null);
    }

    private static void AddPolaris(StationsViewModel stations, string name = "Polaris")
    {
        stations.FormKind = "Polaris";
        stations.FormName = name;
        stations.FormHost = "192.0.2.45";
        stations.FormPassword = "pw";
        stations.AddCommand.Execute(null);
    }

    private static async Task<MainViewModel> ToExport(MainViewModel model)
    {
        await model.RefreshAsync();
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        model.SelectedStage = model.Stages[4];
        return model;
    }

    // ---- STN-004: the station decides the format ------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "STN-004")]
    public async Task A_Polaris_station_gets_a_document_built_from_the_plan_without_a_template_in_its_own_file()
    {
        var (model, stations, _, _) = Create(template: null);
        AddNina(stations);
        AddPolaris(stations);
        await ToExport(model);

        stations.SelectedName = "Polaris";

        Assert.True(model.ExportIsPolaris);
        Assert.True(model.CanExport);                                          // no template needed
        Assert.Contains(model.ExportPreview!.Summary, l => l.Contains("(Polaris)"));
        Assert.EndsWith("-NGC0224-polaris.json", model.ExportFilePath);
        Assert.Contains("no template", model.ExportFormatText);

        await Run(model.ExportCommand);

        var text = File.ReadAllText(model.ExportFilePath!);
        Assert.Contains("\"$type\": \"Sequential\"", text);
        Assert.Contains("\"version\": 1", text);
        Assert.Null(model.SequenceCheck);                                      // the NINA read-back check does not apply
        Assert.Contains("Written", model.ExportFileNote);
    }

    [Fact]
    [Trait("Requirement", "STN-004")]
    public async Task A_NINA_station_still_needs_the_template_and_writes_the_NINA_file()
    {
        var (model, stations, _, _) = Create(template: Path.Combine(_folder, "gone.json"));
        AddNina(stations);
        AddPolaris(stations);
        await ToExport(model);

        stations.SelectedName = "AstroPC";
        Assert.False(model.ExportIsPolaris);
        Assert.False(model.CanExport);
        Assert.Contains("was not found", model.ExportPreview!.Problems.Single());
        Assert.EndsWith("-NGC0224.json", model.ExportFilePath);

        stations.SelectedName = "Polaris";
        Assert.True(model.CanExport);                                          // switching the station switches the format at once
        stations.SelectedName = "AstroPC";
        Assert.False(model.CanExport);
    }

    [Fact]
    [Trait("Requirement", "STN-004")]
    public async Task Without_any_station_the_export_is_the_NINA_sequence_as_before_and_Send_is_not_offered()
    {
        var (model, _, _, _) = Create(Fixture);
        await ToExport(model);

        Assert.False(model.HasExportStations);
        Assert.Null(model.ExportStation);
        Assert.True(model.CanExport);
        Assert.False(model.CanSend);
        Assert.EndsWith("-NGC0224.json", model.ExportFilePath);
    }

    // ---- STN-005: Send --------------------------------------------------------------------------------------------

    private static async Task Run(AsyncRelayCommand command)
    {
        command.Execute(null);
        await command.WaitAsync();
    }

    [Fact]
    [Trait("Requirement", "STN-005")]
    public async Task Send_writes_the_file_reads_the_station_and_shows_what_it_will_replace_before_anything_is_loaded()
    {
        var (model, stations, sender, credentials) = Create(template: null);
        AddPolaris(stations);
        await ToExport(model);
        sender.Inspection = new SendInspection(true, true, "Idle", new[] { "Asterly 2026-11-20 M81 (12 nodes)" }, null);

        await Run(model.SendCommand);

        Assert.True(File.Exists(model.ExportFilePath));                        // what is sent is on disk
        Assert.Equal(SendPhase.Confirm, model.Send.Phase);
        Assert.True(model.Send.CanConfirm);
        Assert.Equal("Replace the sequence in Polaris?", model.Send.Title);
        Assert.Contains(model.Send.Lines, l => l.Contains("Replaces what Polaris holds now: Asterly 2026-11-20 M81 (12 nodes)"));
        Assert.Contains(model.Send.Lines, l => l.Contains("loaded and not started"));
        var call = Assert.Single(sender.Calls);                                // only the read so far
        Assert.Equal(("inspect", "Polaris", "pw"), (call.Call, call.Station, call.Password));
        Assert.Equal("pw", credentials.Secrets["Asterly Polaris Polaris"]);
    }

    [Fact]
    [Trait("Requirement", "STN-005")]
    public async Task Confirming_loads_the_exported_document_and_shows_the_stations_own_validation_and_never_starts()
    {
        var (model, stations, sender, _) = Create(template: null);
        AddPolaris(stations);
        await ToExport(model);

        await Run(model.SendCommand);
        await Run(model.Send.ConfirmCommand);

        Assert.Equal(SendPhase.Done, model.Send.Phase);
        var sent = sender.Calls.Last();
        Assert.Equal("send", sent.Call);
        Assert.Equal(File.ReadAllText(model.ExportFilePath!).TrimEnd(), sent.Json!.TrimEnd());
        Assert.Contains(model.Send.Lines, l => l.Contains("is loaded. It is not started"));
        Assert.Contains("The station's own validation:", model.Send.Lines);
        Assert.Contains("  Target name is empty", model.Send.Lines);
        Assert.Equal(2, sender.Calls.Count);                                   // one read, one load: nothing else is called

        model.Send.CancelCommand.Execute(null);                                // Close
        Assert.False(model.Send.IsOpen);
    }

    [Fact]
    [Trait("Requirement", "STN-005")]
    public async Task A_station_that_is_not_idle_is_refused_and_nothing_is_sent()
    {
        var (model, stations, sender, _) = Create(template: null);
        AddPolaris(stations);
        await ToExport(model);
        sender.Inspection = new SendInspection(true, false, "Running", new[] { "x" }, null);

        await Run(model.SendCommand);

        Assert.Equal(SendPhase.Refused, model.Send.Phase);
        Assert.False(model.Send.CanConfirm);
        Assert.Contains("is Running, not idle", model.Send.Lines[0]);
        await Run(model.Send.ConfirmCommand);                                  // there is nothing to confirm
        Assert.DoesNotContain(sender.Calls, c => c.Call == "send");
    }

    [Fact]
    [Trait("Requirement", "STN-005")]
    public async Task An_unreachable_station_and_a_cancelled_question_send_nothing()
    {
        var (model, stations, sender, _) = Create(template: null);
        AddPolaris(stations);
        await ToExport(model);

        sender.Inspection = new SendInspection(false, false, "unknown", Array.Empty<string>(), "wrong password");
        await Run(model.SendCommand);
        Assert.Equal(SendPhase.Refused, model.Send.Phase);
        Assert.Contains("could not be read: wrong password", model.Send.Lines[0]);

        sender.Inspection = new SendInspection(true, true, "Idle", new[] { "an empty sequence" }, null);
        await Run(model.SendCommand);
        Assert.Equal(SendPhase.Confirm, model.Send.Phase);
        model.Send.CancelCommand.Execute(null);
        Assert.Equal(SendPhase.None, model.Send.Phase);
        await Run(model.Send.ConfirmCommand);
        Assert.DoesNotContain(sender.Calls, c => c.Call == "send");
    }

    [Fact]
    [Trait("Requirement", "STN-005")]
    public async Task A_refusal_by_the_station_is_shown_and_a_changed_export_drops_an_open_question()
    {
        var (model, stations, sender, _) = Create(template: null);
        AddPolaris(stations);
        await ToExport(model);

        await Run(model.SendCommand);
        model.IncludeBackup = !model.IncludeBackup;                            // the export changed: the question is about an old file
        Assert.Equal(SendPhase.None, model.Send.Phase);

        await Run(model.SendCommand);
        sender.Outcome = new SendOutcome(false, Array.Empty<string>(), "the station refused the sequence (400): bad");
        await Run(model.Send.ConfirmCommand);
        Assert.Equal(SendPhase.Failed, model.Send.Phase);
        Assert.Equal("Not loaded into Polaris", model.Send.Title);
        Assert.Contains("did not take it: the station refused the sequence (400): bad", model.Send.Lines[0]);
    }

    [Fact]
    [Trait("Requirement", "STN-005")]
    public async Task A_NINA_send_uses_the_template_export_and_says_NINA_gives_no_validation()
    {
        var (model, stations, sender, _) = Create(Fixture);
        AddNina(stations);
        await ToExport(model);
        sender.Outcome = new SendOutcome(true, Array.Empty<string>(), null);

        await Run(model.SendCommand);
        await Run(model.Send.ConfirmCommand);

        Assert.Equal(SendPhase.Done, model.Send.Phase);
        Assert.Contains("NINA gives no validation over its API", model.Send.Lines.Last());
        Assert.Contains("\"$type\": \"NINA.Sequencer.Container.SequenceRootContainer, NINA.Sequencer\"", sender.Calls.Last().Json);
    }

    [AvaloniaFact]
    [Trait("Requirement", "STN-005")]
    public async Task The_Export_screen_offers_the_station_and_Send_and_shows_the_question_with_its_buttons()
    {
        var (model, stations, sender, _) = Create(template: null);
        AddPolaris(stations);
        await ToExport(model);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var buttons = window.GetVisualDescendants().OfType<Button>().ToList();
        var send = buttons.Single(b => b.Name == "SendButton");
        Assert.True(send.IsEffectivelyVisible);
        Assert.True(send.IsEnabled);
        // #382: a Polaris station makes Send the one primary button, with Export file a secondary right beside it.
        Assert.Contains("primary", send.Classes);
        var exportFile = buttons.Single(b => b.Name == "ExportButton");
        Assert.DoesNotContain("primary", exportFile.Classes);
        Assert.Equal(send.TranslatePoint(default, window)!.Value.Y, exportFile.TranslatePoint(default, window)!.Value.Y, 4.0);
        Assert.False(buttons.Single(b => b.Name == "ChooseTemplateButton").IsEffectivelyVisible);   // a Polaris document has no template
        Assert.False(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SendPanel").IsEffectivelyVisible);

        await Run(model.SendCommand);
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SendPanel").IsEffectivelyVisible);
        var confirm = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SendConfirmButton");
        Assert.True(confirm.IsEffectivelyVisible);
        Assert.Equal("Cancel", window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SendCancelButton").Content);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Replace the sequence in Polaris?");
        Assert.Single(sender.Calls);
    }
}
